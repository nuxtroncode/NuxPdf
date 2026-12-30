using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;

/// <summary>
/// Each row of the tables "When something goes wrong" in docs/guide/forms.md and docs/guide/password-protection.md,
/// made to happen. A row that changes on a page changes here too.
/// </summary>
public static class GuideExceptionTests
{
    private static PdfString Text(string text) => PdfString.FromText(text);

    /// <summary>A form with a push button, a signature field, a field of no known type, a read-only text field and a list box.</summary>
    internal static PdfForm OtherFields() => OtherDocument().Form;

    private static PdfDocument OtherDocument()
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var fields = new PdfArray();
        void Field(string name, params (string Key, PdfObject Value)[] more)
        {
            var widget = new PdfDictionary
            {
                ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref,
                ["Rect"] = new PdfArray(50, 600, 250, 640), ["T"] = Text(name),
            };
            foreach (var (key, value) in more) widget[key] = value;
            fields.Add(new PdfRef(widget));
        }
        Field("button", ("FT", new PdfName("Btn")), ("Ff", new PdfNumber(1 << 16)));
        Field("signature", ("FT", new PdfName("Sig")));
        Field("unknown");
        Field("fixed", ("FT", new PdfName("Tx")), ("Ff", new PdfNumber(1)), ("V", Text("Before")));
        Field("sizes", ("FT", new PdfName("Ch")), ("Opt", new PdfArray(new PdfObject[] { Text("Small"), Text("Large") })), ("DA", new PdfString(Encoding.ASCII.GetBytes("/Helv 10 Tf 0 g"))));
        page.Dictionary["Annots"] = new PdfArray(fields.Items);
        var helvetica = new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica") };
        var resources = new PdfDictionary { ["Font"] = new PdfDictionary { ["Helv"] = new PdfRef(helvetica) } };
        doc.Catalog["AcroForm"] = new PdfRef(new PdfDictionary { ["Fields"] = fields, ["DR"] = resources, ["DA"] = new PdfString(Encoding.ASCII.GetBytes("/Helv 10 Tf 0 g")) });
        return PdfDocument.Open(doc.ToArray());
    }

    private static byte[] Protected(string userPassword = "open-me", string ownerPassword = "change-me", PdfPermissions permissions = PdfPermissions.Print)
    {
        var pdf = PdfDocument.Open(TestSupport.Asset("form.pdf"));
        pdf.Security.Encrypt(userPassword, ownerPassword, permissions);
        return pdf.ToArray();
    }

    /// <summary>
    /// Every row of the two tables, by its page and a number made from its text, with the test that makes it happen.
    /// A row that is added or changed on a page has another number: the test below then says so, until the row's
    /// test has been made to agree with the row and the new number stands here.
    /// </summary>
    private static readonly (string Row, string Test)[] Rows =
    [
        ("forms E8E2A86D", nameof(Forms_OpeningAFileThatIsNotThereThrowsFileNotFoundOrDirectoryNotFound)),
        ("forms 94EA00A9", nameof(Forms_OpeningAFileThatIsNotAPdfThrowsPdfFormatException)),
        ("forms 6C063B8B", nameof(Forms_OpeningAProtectedFileWithoutItsPasswordThrowsPdfPasswordException)),
        ("forms 515D144E", nameof(Forms_APdfWithoutAFormHasNoFieldsAndAskingForOneSaysThatItHasNoForm)),
        ("forms AF7B5654", nameof(Forms_AFieldNameTheFormDoesNotHaveThrowsKeyNotFoundWithTheNameAndFindFieldGivesNull)),
        ("forms 189F5E0E", nameof(Forms_AnOptionARadioGroupOrCheckBoxDoesNotHaveThrowsArgumentExceptionThatListsTheOptions)),
        ("forms EB3523D0", nameof(Forms_SetValueOnAPushButtonASignatureOrAFieldOfNoKnownTypeThrowsInvalidOperation)),
        ("forms 4F09A405", nameof(Forms_SetValueWithNullThrowsArgumentNullAndAnEmptyTextEmptiesATextField)),
        ("forms AC7E3DA8", nameof(Forms_SetCheckedOnAFieldThatIsNotACheckBoxThrowsInvalidOperation)),
        ("forms 2723709E", nameof(Forms_AReadOnlyFieldIsSetWithoutAnException)),
        ("forms 24DA0DFC", nameof(Forms_AValueThatTheFormDoesNotAllowIsSetWithAWarning)),
        ("forms 1B1DED68", nameof(Forms_AValueThatCannotBeDrawnIsSetWithAWarning)),
        ("forms 323E1039", nameof(Forms_ThaiInAFieldOfSeveralLinesIsSetWithAWarning)),
        ("forms DED0AB27", nameof(Forms_AValueThatHasNoRoomIsSetWithAWarning)),
        ("forms 008D370C", nameof(Forms_FlattenRefusesAFormWithAFieldItCannotDrawAndChangesNothing)),
        ("forms BB12622D", nameof(Forms_FlattenRefusesADrawingThatWouldBePlacedWithANumberBeyondTheLimitAndChangesNothing)),
        ("forms DBF2339F", nameof(Forms_FlattenInStrictModeRefusesAPageWhoseContentIsNoStreamAndChangesNothing)),
        ("forms C7C2B31D", nameof(Forms_AfterFlattenThePdfHasNoFormAndAFormKeptFromBeforeHasNoFields)),
        ("forms 7DD1A607", nameof(Forms_SettingAFieldKeptFromBeforeFlattenThrowsInvalidOperation)),
        ("forms D1C5BB2F", nameof(Forms_AFieldOfARemovedPageIsNotThereAndIsNotSet)),
        ("forms DC80164A", nameof(Forms_SavingAFormOpenedWithoutItsOwnerPasswordThrowsPdfPasswordExceptionUnlessOnlyValuesWereChangedAndTheFilePermitsIt)),
        ("forms 18945D83", nameof(Forms_AReadOnlyFieldSetWithoutTheOwnerPasswordIsRefusedWhenTheFileIsSaved)),
        ("forms 209F6E9E", nameof(Forms_SavingIntoAFolderThatDoesNotExistThrowsDirectoryNotFound)),
        ("password-protection 3AAF9516", nameof(Password_EncryptWithoutAnOwnerPasswordThrowsArgumentException)),
        ("password-protection 9D9C2539", nameof(Password_OpeningWithoutThePasswordOrWithAWrongOneThrowsPdfPasswordException)),
        ("password-protection 304C1EF7", nameof(Password_OpeningWithoutThePasswordOrWithAWrongOneThrowsPdfPasswordException)),
        ("password-protection 5EAA029E", nameof(Password_AWrongPasswordForAFileWhoseEncryptionDictionaryWasDamagedSaysSo)),
        ("password-protection B7D0934F", nameof(Password_OpeningAFileWhoseEncryptionDictionaryIsMissingThrowsPdfFormatException)),
        ("password-protection 4CC5A9C7", nameof(Password_InABrowserAProtectedFileIsNeitherOpenedNorSaved)),
        ("password-protection 26337BE5", nameof(Password_ProtectionThatNuxPdfCannotOpenThrowsNotSupported)),
        ("password-protection 2D9336AB", nameof(Password_SavingOrCopyingAFileWithAStreamNuxPdfCannotReadThrowsNotSupported)),
        ("password-protection 018CDC6E", nameof(Password_OpeningAFileWhoseEncryptionDictionaryHasAFaultInStrictModeThrowsPdfFormatException)),
        ("password-protection D09EE768", nameof(Password_SavingAFileWhoseProtectionCannotBeWrittenBackThrowsNotSupportedUntilEncryptOrRemoveEncryption)),
        ("password-protection 4ADA1049", nameof(Password_SavingAFileOpenedWithOnlyItsUserPasswordThrowsPdfPasswordExceptionEvenAfterEncrypt)),
        ("password-protection F6333CD4", nameof(Password_AFileThatOpensWithoutAPasswordIsRefusedWhatItsPermissionsDoNotAllow)),
        ("password-protection F7076953", nameof(Password_AFileThatOpensWithoutAPasswordIsRefusedWhatItsPermissionsDoNotAllow)),
        ("password-protection 2BEBA814", nameof(Password_CopyingThePagesOfAFileOpenedWithOnlyItsUserPasswordThrowsPdfPasswordException)),
        ("password-protection 38DD710D", nameof(Password_SavingADocumentThatReceivedPagesOfAProtectedFileThrowsInvalidOperationUntilEncryptOrRemoveEncryption)),
        ("password-protection 5FB48B70", nameof(Password_OpeningAFileThatIsNotThereOrIsDamagedThrows)),
        ("password-protection 1ED5062F", nameof(Password_OpeningAFileThatIsNotThereOrIsDamagedThrows)),
    ];

    [Fact]
    public static void EveryRowOfTheTablesIsTheOneItsTestWasWrittenFor()
    {
        var onThePages = new Dictionary<string, string>();
        foreach (string page in new[] { "forms", "password-protection" })
        {
            var lines = File.ReadAllLines(Path.Combine(GuideSamples.PagesFolder, page + ".md")).SkipWhile(line => line != "## When something goes wrong").Skip(1);
            foreach (string row in lines.TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal)).Where(line => line.StartsWith("| ", StringComparison.Ordinal)).Skip(2))
                onThePages.Add(page + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(row.Trim())))[..8], row);
        }
        var changed = onThePages.Where(row => !Rows.Any(known => known.Row == row.Key)).Select(row => row.Key + ": " + row.Value).ToList();
        TestSupport.True(changed.Count == 0, "Rows that were added or changed. Make the test of each agree with it, then put its page and number in Rows:\n" + string.Join("\n", changed));
        var gone = Rows.Where(known => !onThePages.ContainsKey(known.Row)).Select(known => known.Row + ", the row of " + known.Test).ToList();
        TestSupport.True(gone.Count == 0, "Rows that are no longer on their page, or have changed:\n" + string.Join("\n", gone));
    }

    /// <summary>A file that is not there, in a folder that is.</summary>
    private static string MissingFile() => Path.Combine(Path.GetTempPath(), "nuxpdf-" + Guid.NewGuid().ToString("N") + ".pdf");

    /// <summary>A file in a folder that is not there.</summary>
    private static string MissingFolder() => Path.Combine(Path.GetTempPath(), "nuxpdf-" + Guid.NewGuid().ToString("N"), "form.pdf");

    // ---- docs/guide/forms.md ----------------------------------------------------------------------------------

    [Fact]
    public static void Forms_AValueThatCannotBeDrawnIsSetWithAWarning()
    {
        var pdf = PdfDocument.Open(TestSupport.Asset("form-multiline.pdf"));
        pdf.Form["comments"].SetValue("山田");
        Assert.Equal("山田", pdf.Form["comments"].Value);
        Assert.Equal(PdfWarningKind.FieldNotDrawn, Assert.Single(pdf.Warnings).Kind);
        pdf.Form.Font = new PdfFontFamily(PdfFontFace.FromBytes(TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Regular"), "Test", "山田")));
        pdf.Form["comments"].SetValue("山田");
        Assert.Empty(pdf.Warnings);
    }

    [Fact]
    public static void Forms_ThaiInAFieldOfSeveralLinesIsSetWithAWarning()
    {
        var pdf = PdfDocument.Open(TestSupport.Asset("form-multiline.pdf"));
        pdf.Form.Font = new PdfFontFamily(PdfFontFace.FromBytes(TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Regular"), "Test", "นา")));
        pdf.Form["comments"].SetValue("นา");
        Assert.Equal("นา", pdf.Form["comments"].Value);
        Assert.Equal(PdfWarningKind.FieldMayShowEmpty, Assert.Single(pdf.Warnings).Kind);
        pdf.Form.Flatten();
        Assert.Empty(pdf.Warnings);
    }

    [Fact]
    public static void Forms_AValueThatHasNoRoomIsSetWithAWarning()
    {
        string value = string.Concat(Enumerable.Repeat("Ada Lovelace ", 7));
        var pdf = PdfDocument.Open(TestSupport.Asset("form.pdf"));
        pdf.Form["name"].SetValue(value);
        Assert.Equal(value, pdf.Form["name"].Value);
        Assert.Equal(PdfWarningKind.FieldValueCut, Assert.Single(pdf.Warnings).Kind);
        pdf.Form["name"].SetValue("Ada Lovelace");
        Assert.Empty(pdf.Warnings);
    }

    [Fact]
    public static void Forms_OpeningAFileThatIsNotThereThrowsFileNotFoundOrDirectoryNotFound()
    {
        Assert.Throws<FileNotFoundException>(() => PdfDocument.Open(MissingFile()));
        Assert.Throws<DirectoryNotFoundException>(() => PdfDocument.Open(MissingFolder()));
    }

    [Fact]
    public static void Forms_OpeningAFileThatIsNotAPdfThrowsPdfFormatException() =>
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(Encoding.ASCII.GetBytes("This is a text file that somebody named form.pdf.")));

    [Fact]
    public static void Forms_OpeningAProtectedFileWithoutItsPasswordThrowsPdfPasswordException() =>
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(Protected()));

    [Fact]
    public static void Forms_APdfWithoutAFormHasNoFieldsAndAskingForOneSaysThatItHasNoForm()
    {
        var pdf = PdfDocument.Open(new Document().Render().ToArray());
        Assert.Empty(pdf.Form.Fields);
        Assert.Contains("the PDF has no form fields", Assert.Throws<KeyNotFoundException>(() => pdf.Form["name"].SetValue("x")).Message);
    }

    [Fact]
    public static void Forms_AFieldNameTheFormDoesNotHaveThrowsKeyNotFoundWithTheNameAndFindFieldGivesNull()
    {
        var form = PdfDocument.Open(TestSupport.Asset("form.pdf")).Form;
        var thrown = Assert.Throws<KeyNotFoundException>(() => form["nmae"]);
        Assert.Contains("'nmae'", thrown.Message);
        Assert.Null(form.FindField("nmae"));
        Assert.Contains(form.Fields, field => field.Name == "name");
    }

    [Fact]
    public static void Forms_AnOptionARadioGroupOrCheckBoxDoesNotHaveThrowsArgumentExceptionThatListsTheOptions()
    {
        var form = PdfDocument.Open(TestSupport.Asset("form.pdf")).Form;
        var radio = Assert.Throws<ArgumentException>(() => form["color"].SetValue("purple"));
        Assert.Contains("red, blue", radio.Message);
        var box = Assert.Throws<ArgumentException>(() => form["agree"].SetValue("On"));
        Assert.Contains("Yes", box.Message);
        // What to do: one of its States, or Off to clear it.
        form["color"].SetValue(form["color"].States[1]);
        Assert.Equal("blue", form["color"].Value);
        form["color"].SetValue("Off");
        form["agree"].SetValue("Yes");
        Assert.True(form["agree"].IsChecked);
        form["agree"].SetValue("Off");
        Assert.False(form["agree"].IsChecked);
    }

    [Fact]
    public static void Forms_SetValueOnAPushButtonASignatureOrAFieldOfNoKnownTypeThrowsInvalidOperation()
    {
        var form = OtherFields();
        Assert.Equal(PdfFieldType.PushButton, form["button"].Type);
        Assert.Equal(PdfFieldType.Signature, form["signature"].Type);
        Assert.Equal(PdfFieldType.Unknown, form["unknown"].Type);
        foreach (string name in new[] { "button", "signature", "unknown" })
            Assert.Throws<InvalidOperationException>(() => form[name].SetValue("x"));
    }

    [Fact]
    public static void Forms_SetValueWithNullThrowsArgumentNullAndAnEmptyTextEmptiesATextField()
    {
        var form = PdfDocument.Open(TestSupport.Asset("form.pdf")).Form;
        foreach (string name in new[] { "name", "agree", "color" })
            Assert.Throws<ArgumentNullException>(() => form[name].SetValue(null!));
        Assert.Throws<ArgumentNullException>(() => OtherFields()["sizes"].SetValue(null!));
        form["name"].SetValue("Ada");
        form["name"].SetValue("");
        Assert.Equal("", form["name"].Value);
    }

    [Fact]
    public static void Forms_SetCheckedOnAFieldThatIsNotACheckBoxThrowsInvalidOperation()
    {
        var form = PdfDocument.Open(TestSupport.Asset("form.pdf")).Form;
        Assert.Throws<InvalidOperationException>(() => form["color"].SetChecked(true));
        Assert.Throws<InvalidOperationException>(() => form["name"].SetChecked(true));
        form["color"].SetValue("red");   // what to do
        Assert.Equal("red", form["color"].Value);
    }

    [Fact]
    public static void Forms_AReadOnlyFieldIsSetWithoutAnException()
    {
        var field = OtherFields()["fixed"];
        Assert.True(field.IsReadOnly);
        field.SetValue("After");
        Assert.Equal("After", field.Value);
    }

    [Fact]
    public static void Forms_AValueThatTheFormDoesNotAllowIsSetWithAWarning()
    {
        var pdf = OtherDocument();
        var form = pdf.Form;
        form["sizes"].SetValue("Medium");
        Assert.Equal(PdfWarningKind.FieldValueNotAllowed, Assert.Single(pdf.Warnings).Kind);
        // What to do: one of its options, or a shorter text.
        form["sizes"].SetValue(form["sizes"].Options[1]);
        Assert.Empty(pdf.Warnings);
        form["fixed"].Dictionary["MaxLen"] = new PdfNumber(5);
        form["fixed"].SetValue("123456");
        Assert.Equal(PdfWarningKind.FieldValueNotAllowed, Assert.Single(pdf.Warnings).Kind);
        form["fixed"].SetValue("123456"[..form["fixed"].MaxLength!.Value]);
        Assert.Empty(pdf.Warnings);
        form["fixed"].SetValue("Before");
        form["sizes"].SetValue("Medium");
        Assert.Equal("Medium", form["sizes"].Value);
        form.Flatten();
        string drawn = pdf.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(value => Encoding.Latin1.GetString(((PdfStream)value.Resolve()).Decode())).Single(content => !content.Contains("(Before) Tj"));
        Assert.Contains("(Small) Tj", drawn);
        Assert.Contains("(Large) Tj", drawn);
        Assert.DoesNotContain("Medium", drawn);
        Assert.DoesNotContain(" re f Q", drawn);   // no option on light blue
    }

    [Fact]
    public static void Forms_AfterFlattenThePdfHasNoFormAndAFormKeptFromBeforeHasNoFields()
    {
        var pdf = PdfDocument.Open(TestSupport.Asset("form.pdf"));
        var form = pdf.Form;
        form.Flatten();
        Assert.Empty(pdf.Form.Fields);
        Assert.Empty(form.Fields);
        Assert.Throws<KeyNotFoundException>(() => form["name"]);
    }

    [Fact]
    public static void Forms_FlattenRefusesAFormWithAFieldItCannotDrawAndChangesNothing()
    {
        var pdf = PdfDocument.Open(TestSupport.Asset("form.pdf"));
        var form = pdf.Form;
        form["name"].SetValue("سلام");
        var refused = Assert.Throws<PdfNotSupportedException>(() => form.Flatten());
        Assert.Contains("'name'", refused.Message);
        Assert.Contains("U+0633", refused.Message);
        Assert.DoesNotContain("سلام", refused.Message);   // the value is not in the message
        // Nothing has been changed, so the form can be saved as it is, or flattened once the value is one that can be drawn.
        Assert.Same(form, pdf.Form);
        Assert.Equal("سلام", PdfDocument.Open(pdf.ToArray()).Form["name"].Value);
        form["name"].SetValue("Omega");
        form.Flatten();
        Assert.Empty(pdf.Form.Fields);
    }

    [Fact]
    public static void Forms_FlattenRefusesADrawingThatWouldBePlacedWithANumberBeyondTheLimitAndChangesNothing()
    {
        // A drawing 0.0002 points wide on a widget a million points wide: placed at 5,000,000,000 times its size.
        var appearance = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 0.0002 0.0002]", Encoding.Latin1.GetBytes("0 0 1 rg 0 0 0.0002 0.0002 re f"));
        byte[] file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Annots [4 0 R]>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (f) /F 4 /Rect [0 0 1000000 1000000] /P 3 0 R /AP <</N 5 0 R>>>>",
            appearance);
        var pdf = PdfDocument.Open(file);
        string before = TestSupport.ContentOf(pdf.Pages[0]);
        string message = Assert.Throws<PdfNotSupportedException>(() => pdf.Form.Flatten()).Message;
        Assert.Contains("beyond 2147483647", message);
        Assert.Contains("a widget of 'f'", message);
        Assert.Equal(before, TestSupport.ContentOf(pdf.Pages[0]));
        Assert.Single(pdf.Form.Fields);
    }

    [Fact]
    public static void Forms_FlattenInStrictModeRefusesAPageWhoseContentIsNoStreamAndChangesNothing()
    {
        // The page names a number as its content. Flatten draws on the page, so it is where that is found.
        var appearance = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 20]", Encoding.Latin1.GetBytes("BT (old) Tj ET"));
        byte[] file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Contents 7 /Annots [4 0 R]>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (f) /F 4 /Rect [0 0 100 20] /V (old) /P 3 0 R /AP <</N 5 0 R>>>>",
            appearance);
        var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        string message = Assert.Throws<PdfFormatException>(() => strict.Form.Flatten()).Message;
        Assert.Contains("page 1 (object 3) names as its content (/Contents) is a number", message);
        Assert.Single(strict.Form.Fields);
        Assert.NotNull(strict.Pages[0].Dictionary.Get("Annots"));

        // Without Strict the form is flattened, the page is left without what could not be used, and a warning says so.
        var pdf = PdfDocument.Open(file);
        pdf.Form.Flatten();
        Assert.Empty(pdf.Form.Fields);
        Assert.Equal(PdfWarningKind.ObjectRepaired, Assert.Single(pdf.Warnings).Kind);
        Assert.Contains(" Do", TestSupport.ContentOf(pdf.Pages[0]));
    }

    /// <summary>A field that was only on a page that was removed.</summary>
    [Fact]
    public static void Forms_AFieldOfARemovedPageIsNotThereAndIsNotSet()
    {
        var pdf = PdfDocument.Open(TestSupport.Asset("form.pdf"));
        var kept = pdf.Form.Fields.First(field => field.Type == PdfFieldType.Text);
        var box = pdf.Form.Fields.First(field => field.Type == PdfFieldType.CheckBox);
        pdf.AddPage();
        pdf.RemovePage(0);
        Assert.Null(pdf.Form.FindField(kept.Name));
        Assert.Contains("removed", Assert.Throws<KeyNotFoundException>(() => pdf.Form[kept.Name]).Message);
        Assert.Contains("removed", Assert.Throws<InvalidOperationException>(() => kept.SetValue("x")).Message);
        Assert.Contains("removed", Assert.Throws<InvalidOperationException>(() => box.SetChecked(true)).Message);
    }

    [Fact]
    public static void Forms_SettingAFieldKeptFromBeforeFlattenThrowsInvalidOperation()
    {
        var pdf = PdfDocument.Open(TestSupport.Asset("form.pdf"));
        var (name, agree, color) = (pdf.Form["name"], pdf.Form["agree"], pdf.Form["color"]);
        pdf.Form.Flatten();
        Assert.Contains("'name'", Assert.Throws<InvalidOperationException>(() => name.SetValue("Late")).Message);
        Assert.Throws<InvalidOperationException>(() => agree.SetChecked(true));
        Assert.Throws<InvalidOperationException>(() => color.SetValue("red"));
        Assert.Equal("", name.Value);   // nothing was set
    }

    [Fact]
    public static void Forms_SavingAFormOpenedWithoutItsOwnerPasswordThrowsPdfPasswordExceptionUnlessOnlyValuesWereChangedAndTheFilePermitsIt()
    {
        // The file does not permit filling in.
        var pdf = PdfDocument.Open(Protected(), "open-me");
        pdf.Form["name"].SetValue("Ada");
        Assert.Contains("this one does not", Assert.Throws<PdfPasswordException>(() => pdf.ToArray()).Message);
        // It does, and something else was changed: the message says what is allowed and what was found.
        var permitted = PdfDocument.Open(Protected(permissions: PdfPermissions.FillForms), "open-me");
        permitted.Form["name"].SetValue("Ada");
        permitted.Language = "en";
        string message = Assert.Throws<PdfPasswordException>(() => permitted.ToArray()).Message;
        Assert.Contains("fields that were set by PdfFormField.SetValue and SetChecked, with nothing else changed", message);
        Assert.Contains("the document catalog", message);
        // What to do: change nothing but the values.
        var filled = PdfDocument.Open(Protected(permissions: PdfPermissions.FillForms), "open-me");
        filled.Form["name"].SetValue("Ada");
        Assert.Equal("Ada", PdfDocument.Open(filled.ToArray(), "open-me").Form["name"].Value);
    }

    [Fact]
    public static void Forms_AReadOnlyFieldSetWithoutTheOwnerPasswordIsRefusedWhenTheFileIsSaved()
    {
        var made = OtherDocument();
        made.Security.Encrypt("", "change-me", PdfPermissions.FillForms);
        byte[] locked = made.ToArray();
        var pdf = PdfDocument.Open(locked);
        pdf.Form["fixed"].SetValue("After");
        Assert.Equal("After", pdf.Form["fixed"].Value);
        Assert.Contains("the field 'fixed' was set, and the file marks it as read-only", Assert.Throws<PdfPasswordException>(() => pdf.ToArray()).Message);
        // What to do: leave such fields as they are, or open the file with the owner password.
        Assert.NotEmpty(PdfDocument.Open(locked).ToArray());
        var owner = PdfDocument.Open(locked, "change-me");
        owner.Form["fixed"].SetValue("After");
        Assert.Equal("After", PdfDocument.Open(owner.ToArray()).Form["fixed"].Value);
    }

    [Fact]
    public static void Forms_SavingAFormWithTheOwnerPasswordIsAllowed()
    {
        // What to do: open it with the owner password.
        var owner = PdfDocument.Open(Protected(), "change-me");
        owner.Form["name"].SetValue("Ada");
        Assert.Equal("Ada", PdfDocument.Open(owner.ToArray(), "open-me").Form["name"].Value);
    }

    [Fact]
    public static void Forms_SavingIntoAFolderThatDoesNotExistThrowsDirectoryNotFound() =>
        Assert.Throws<DirectoryNotFoundException>(() => PdfDocument.Open(TestSupport.Asset("form.pdf")).Save(MissingFolder()));

    // ---- docs/guide/password-protection.md ------------------------------------------------------------------

    [Fact]
    public static void Password_InABrowserAProtectedFileIsNeitherOpenedNorSaved()
    {
        // Every way in and out is in InABrowserTests.
        string opened = Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(Protected(), new PdfOpenOptions { Password = "open-me", AsInABrowser = true })).Message;
        var pdf = PdfDocument.Open(TestSupport.Asset("form.pdf"));
        pdf.Security.AsInABrowser = true;
        pdf.Security.Encrypt("open-me", "change-me");
        string saved = Assert.Throws<PdfNotSupportedException>(() => pdf.ToArray()).Message;
        foreach (string message in new[] { opened, saved }) Assert.Contains("in a browser", message, StringComparison.Ordinal);
    }

    [Fact]
    public static void Password_EncryptWithoutAnOwnerPasswordThrowsArgumentException()
    {
        var pdf = new Document().Render();
        Assert.Equal("ownerPassword", Assert.Throws<ArgumentException>(() => pdf.Security.Encrypt("open-me", "")).ParamName);
        Assert.Equal("ownerPassword", Assert.Throws<ArgumentException>(() => pdf.Security.Encrypt("open-me", null!)).ParamName);
    }

    [Fact]
    public static void Password_OpeningWithoutThePasswordOrWithAWrongOneThrowsPdfPasswordException()
    {
        byte[] data = Protected();
        Assert.Contains("password protected", Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(data)).Message);
        foreach (string? none in new[] { "", null })
            Assert.Contains("password protected", Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(data, none)).Message);
        Assert.Contains("not correct", Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(data, "a guess")).Message);
        Assert.Equal(2, PdfDocument.Open(data, "open-me").Pages.Count);   // the right one opens it
    }

    [Fact]
    public static void Password_ProtectionThatNuxPdfCannotOpenThrowsNotSupported()
    {
        // The file says it is protected with a certificate.
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(TestSupport.Asset("enc-aes256.pdf")));
        Assert.Contains("/Filter /Standard", text);
        byte[] data = Encoding.Latin1.GetBytes(text.Replace("/Filter /Standard", "/Filter /PubSec  "));
        foreach (string password in new[] { "", "user", "owner" })
            Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(data, password));
    }

    [Fact]
    public static void Password_SavingOrCopyingAFileWithAStreamNuxPdfCannotReadThrowsNotSupported()
    {
        // The file opens with its owner password. The content of its page names a crypt filter the file does not define.
        byte[] data = CryptFilterTests.AFileWithAStreamThatCannotBeRead();
        var pdf = PdfDocument.Open(data, "owner");
        Assert.Contains("object 5", Assert.Throws<PdfNotSupportedException>(() => pdf.ToArray()).Message);
        Assert.Throws<PdfNotSupportedException>(() => pdf.Save(new MemoryStream()));
        Assert.Throws<PdfNotSupportedException>(() => pdf.Save(MissingFile()));
        Assert.Throws<PdfNotSupportedException>(() => new PdfDocument().ImportPages(pdf));
        Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Merge(PdfDocument.Open(data, "owner")));
    }

    [Fact]
    public static void Password_SavingAFileWhoseProtectionCannotBeWrittenBackThrowsNotSupportedUntilEncryptOrRemoveEncryption()
    {
        // The first file encrypts its attachment and nothing else: saved with its protection, the attachment would go
        // by the filter of the other streams, which leaves it in the clear. The second is an AES-256 file in which
        // an entry of the encryption dictionary is damaged.
        foreach (byte[] data in new[] { CryptFilterTests.Samples().First().Pdf, ProtectionKeptTests.Aes256WithADamagedEntry() })
        {
            var pdf = PdfDocument.Open(data, "owner");
            using var stream = new MemoryStream();
            var refused = Assert.Throws<PdfNotSupportedException>(() => pdf.Save(stream));
            Assert.Contains("cannot write back", refused.Message);
            Assert.Equal(0, stream.Length);   // nothing is written
            Assert.Throws<PdfNotSupportedException>(() => pdf.ToArray());
            // What to do: one of the two calls.
            pdf.Security.Encrypt("open-me", "change-me");
            Assert.Single(PdfDocument.Open(pdf.ToArray(), "open-me").Pages);
            pdf.Security.RemoveEncryption();
            Assert.False(PdfDocument.Open(pdf.ToArray()).Security.WasEncrypted);
        }
        // Opened without the owner password, neither call is allowed: the message says to open it with that password.
        var withoutOwner = PdfDocument.Open(CryptFilterTests.Samples().Select(sample => sample.Pdf).First(OpensWithTheUserPassword), "user");
        Assert.False(withoutOwner.Security.HasOwnerAccess);
        string message = Assert.Throws<PdfNotSupportedException>(() => withoutOwner.ToArray()).Message;
        Assert.Contains("cannot write back", message);
        Assert.Contains("It was opened without its owner password: open it with its owner password and call Security.Encrypt(...)", message);
        withoutOwner.Security.RemoveEncryption();
        Assert.Contains("only with its owner password", Assert.Throws<PdfPasswordException>(() => withoutOwner.ToArray()).Message);
        static bool OpensWithTheUserPassword(byte[] data)
        {
            try { return !PdfDocument.Open(data, "user").Security.HasOwnerAccess; }
            catch (PdfPasswordException) { return false; }
        }
    }

    [Fact]
    public static void Password_AWrongPasswordForAFileWhoseEncryptionDictionaryWasDamagedSaysSo()
    {
        // The right owner password, and the entry it is checked against has a character that is no digit.
        Assert.Contains("the password may be right all the same", Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(ProtectionKeptTests.WithADamagedOwnerEntry(), "owner")).Message);
    }

    [Fact]
    public static void Password_OpeningAFileWhoseEncryptionDictionaryIsMissingThrowsPdfFormatException()
    {
        // The trailer names an encryption dictionary that the file does not have.
        foreach (string password in new[] { "", "user", "owner" })
            Assert.Contains("its encryption dictionary, which says how, is missing or damaged", Assert.Throws<PdfFormatException>(() => PdfDocument.Open(ProtectionKeptTests.WithoutItsEncryptionDictionary(), password)).Message);
    }

    [Fact]
    public static void Password_OpeningAFileWhoseEncryptionDictionaryHasAFaultInStrictModeThrowsPdfFormatException()
    {
        // An AES-256 file that leaves out /Perms. Without Strict it opens, says what it lacks, and is saved with it.
        byte[] data = ProtectionKeptTests.Aes256WithoutPerms();
        foreach (string password in new[] { "user", "owner" })
            Assert.Contains("/Perms", Assert.Throws<PdfFormatException>(() => PdfDocument.Open(data, new PdfOpenOptions { Password = password, Strict = true })).Message);
        var pdf = PdfDocument.Open(data, "owner");
        Assert.Contains("/Perms", Assert.Single(pdf.Warnings).Message);
        var copy = PdfDocument.Open(pdf.ToArray(), new PdfOpenOptions { Password = "user", Strict = true });
        Assert.Empty(copy.Warnings);
    }

    [Fact]
    public static void Password_SavingAFileOpenedWithOnlyItsUserPasswordThrowsPdfPasswordExceptionEvenAfterEncrypt()
    {
        var pdf = PdfDocument.Open(Protected(), "open-me");
        Assert.False(pdf.Security.HasOwnerAccess);
        Assert.True(pdf.Security.WasEncrypted);
        Assert.Throws<PdfPasswordException>(() => pdf.ToArray());
        Assert.Throws<PdfPasswordException>(() => pdf.Save(new MemoryStream()));
        Assert.Throws<PdfPasswordException>(() => pdf.Save(MissingFile()));
        pdf.Security.Encrypt("open-me", "change-me");
        Assert.Throws<PdfPasswordException>(() => pdf.ToArray());
        // A file that permits filling in its form is saved with nothing but values changed, and not after Encrypt.
        var permitted = PdfDocument.Open(Protected(permissions: PdfPermissions.FillForms), "open-me");
        permitted.Form["name"].SetValue("Ada");
        Assert.NotEmpty(permitted.ToArray());
        permitted.Security.Encrypt("open-me", "change-me");
        Assert.Contains("Security.Encrypt was called", Assert.Throws<PdfPasswordException>(() => permitted.ToArray()).Message);
        // What to do: the owner password.
        var owner = PdfDocument.Open(Protected(), "change-me");
        Assert.True(owner.Security.HasOwnerAccess);
        Assert.NotEmpty(owner.ToArray());
    }

    [Fact]
    public static void Password_AFileThatOpensWithoutAPasswordIsRefusedWhatItsPermissionsDoNotAllow()
    {
        var made = OtherDocument();
        made.Security.Encrypt("", "change-me", PdfPermissions.Annotate);
        byte[] file = made.ToArray();
        var pdf = PdfDocument.Open(file);
        pdf.Language = "en";
        Assert.Contains("does not give: Modify.", Assert.Throws<PdfPasswordException>(() => pdf.ToArray()).Message);
        foreach (Action<PdfDocument> call in new Action<PdfDocument>[] { doc => doc.Security.Encrypt("", "mine"), doc => doc.Security.RemoveEncryption() })
        {
            pdf = PdfDocument.Open(file);
            call(pdf);
            Assert.Throws<PdfPasswordException>(() => pdf.ToArray());
        }
        foreach (Action<PdfDocument> call in new Action<PdfDocument>[] { doc => new PdfDocument().ImportPages(doc), doc => PdfDocument.Merge(doc), doc => doc.Pages[0].ReadText() })
        {
            Assert.Contains("CopyContent", Assert.Throws<PdfPasswordException>(() => call(PdfDocument.Open(file))).Message);
            call(PdfDocument.Open(file, "change-me"));
        }
    }

    [Fact]
    public static void Password_CopyingThePagesOfAFileOpenedWithOnlyItsUserPasswordThrowsPdfPasswordException()
    {
        var pdf = PdfDocument.Open(Protected(), "open-me");
        Assert.Throws<PdfPasswordException>(() => new PdfDocument().ImportPages(pdf));
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Merge(pdf));
        Assert.Equal(2, PdfDocument.Merge(PdfDocument.Open(Protected(), "change-me")).Pages.Count);
    }

    [Fact]
    public static async Task Password_SavingADocumentThatReceivedPagesOfAProtectedFileThrowsInvalidOperationUntilEncryptOrRemoveEncryption()
    {
        byte[] data = Protected();
        var plain = PdfDocument.Open(TestSupport.Asset("form.pdf"));
        var other = PdfDocument.Open(Protected("their-user", "their-owner"), "their-owner");
        var receivers = new (string What, Func<PdfDocument> Make)[]
        {
            ("a new document", () => { var doc = new PdfDocument(); doc.ImportPages(PdfDocument.Open(data, "change-me")); return doc; }),
            ("a merge", () => PdfDocument.Merge(plain, PdfDocument.Open(data, "change-me"))),
            ("a file that was not protected", () => { var doc = PdfDocument.Open(TestSupport.Asset("form.pdf")); doc.ImportPages(PdfDocument.Open(data, "change-me")); return doc; }),
            ("a file protected with other passwords", () => { var doc = PdfDocument.Open(data, "change-me"); doc.ImportPages(other); return doc; }),
        };
        foreach (var (what, make) in receivers)
        {
            var doc = make();
            string missing = MissingFile();
            foreach (var call in new Func<Task>[] { () => Task.FromResult(doc.ToArray()), () => { doc.Save(missing); return Task.CompletedTask; }, () => doc.SaveAsync(missing, TestContext.Current.CancellationToken) })
            {
                var refused = await Assert.ThrowsAsync<InvalidOperationException>(call);
                Assert.Contains("Security.Encrypt(...)", refused.Message);
                Assert.Contains("Security.RemoveEncryption()", refused.Message);
            }
            Assert.False(File.Exists(missing), what + ": nothing is written");
            // What to do: one of the two calls.
            doc.Security.Encrypt("new-user", "new-owner");
            Assert.True(PdfDocument.Open(doc.ToArray(), "new-owner").Security.HasOwnerAccess, what);
            var removed = make();
            removed.Security.RemoveEncryption();
            Assert.False(PdfDocument.Open(removed.ToArray()).Security.WasEncrypted, what);
        }
    }

    [Fact]
    public static void Password_OpeningAFileThatIsNotThereOrIsDamagedThrows()
    {
        Assert.Throws<FileNotFoundException>(() => PdfDocument.Open(MissingFile(), "open-me"));
        Assert.Throws<DirectoryNotFoundException>(() => PdfDocument.Open(MissingFolder(), "open-me"));
        byte[] data = Protected();
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(data.AsSpan(0, 40).ToArray(), "open-me"));
    }
}

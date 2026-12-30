using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// <see cref="PdfDocument.Form"/> is never null (NUXPDF-310). A document without a form has one with no fields, of which nothing is in the
/// file, and it is the same object whatever comes to the document or goes.
/// </summary>
public static class NoFormTests
{
    private static byte[] File(string catalog = "") => RawPdf.Build("/Root 1 0 R /ID [<0102> <0102>]", [
        "<</Type /Catalog /Pages 2 0 R" + catalog + ">>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources <<>>>>"]);

    private static byte[] FileWithForm(int pages = 1) => RawPdf.Build("/Root 1 0 R /ID [<0102> <0102>]", [
        "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DR <</Font <</F 5 0 R>>>>>>>>",
        $"<</Type /Pages /Kids [3 0 R{(pages == 2 ? " 6 0 R" : "")}] /Count {pages}>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources <<>> /Annots [4 0 R]>>",
        "<</Type /Annot /Subtype /Widget /FT /Tx /T (f) /F 4 /Rect [20 100 280 120] /DA (/F 10 Tf 0 g) /P 3 0 R>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources <<>>>>"]);

    private static byte[] Saved(PdfDocument doc)
    {
        doc.Reproducible = true;
        return doc.ToArray();
    }

    /// <summary>All that a program can do with a form that has no fields.</summary>
    private static void Use(PdfDocument doc)
    {
        var form = doc.Form;
        Assert.Empty(form.Fields);
        Assert.Null(form.FindField("f"));
        Assert.Throws<KeyNotFoundException>(() => form["f"]);
        form.Font = PdfFontFamily.Tinos;
        form.Flatten();
        Assert.Same(form, doc.Form);
        Assert.Same(PdfFontFamily.Tinos, doc.Form.Font);
        Assert.Empty(doc.Form.Fields);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" /AcroForm null")]
    [InlineData(" /AcroForm 7")]
    [InlineData(" /AcroForm [3 0 R]")]
    [InlineData(" /AcroForm 99 0 R")]
    public static void AskingForAFormThatIsNotThereWritesNothing(string catalog)
    {
        foreach (bool strict in new[] { false, true })
        {
            PdfDocument Open() => PdfDocument.Open(File(catalog), new PdfOpenOptions { Strict = strict });
            PdfDocument left = Open(), asked = Open();
            Use(asked);
            True(asked.AsOpened, "it is as it was opened");
            Equal(left.Catalog.ContainsKey("AcroForm"), asked.Catalog.ContainsKey("AcroForm"));
            byte[] without = Saved(left);
            Assert.Equal(without, Saved(asked));
            Assert.Equal(left.Warnings.Select(warning => warning.Message), asked.Warnings.Select(warning => warning.Message));
            // A program can also ask between two saves.
            Use(left);
            Assert.Equal(without, Saved(left));
        }
    }

    /// <summary>A document that is changed loses its mark of PDF/A, and one that was only asked for its form keeps it.</summary>
    [Fact]
    public static void AskingDoesNotCountAsAChange()
    {
        byte[] file = new Document { PdfA = PdfALevel.A2u, Title = "A" }.Render().ToArray();
        var asked = PdfDocument.Open(file);
        Use(asked);
        asked.ToArray();
        Assert.Empty(asked.Warnings);
        var changed = PdfDocument.Open(file);
        _ = changed.Catalog;
        changed.ToArray();
        Equal(PdfWarningKind.ConformanceMarkRemoved, Assert.Single(changed.Warnings).Kind);
        // A form that is there gives out fields, which can be changed.
        var filled = PdfDocument.Open(FileWithForm());
        _ = filled.Form;
        True(!filled.AsOpened, "it can have been changed");
    }

    [Fact]
    public static void ANewDocumentHasAFormWithoutFieldsToo()
    {
        PdfDocument Made() => new Document { Title = "A" }.Render();
        PdfDocument left = Made(), asked = Made();
        Use(asked);
        (left.Info.CreationDate, asked.Info.CreationDate) = (DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        Assert.Equal(Saved(left), Saved(asked));
        Use(new PdfDocument());
    }

    [Fact]
    public static void TheMessageSaysThatThePdfHasNoFormFields()
    {
        var pdf = PdfDocument.Open(File());
        Equal("There is no field named 'name': the PDF has no form fields. FindField gives null instead of throwing.", Assert.Throws<KeyNotFoundException>(() => pdf.Form["name"]).Message);
        Assert.Contains("named '': the PDF has no form fields", Assert.Throws<KeyNotFoundException>(() => pdf.Form[null!]).Message);
        Assert.Contains("The form has no field named 'name'. Its fields are: 'f'.", Assert.Throws<KeyNotFoundException>(() => PdfDocument.Open(FileWithForm()).Form["name"]).Message);
    }

    /// <summary>A form that a program holds has the fields that come: with a field that is added, and with pages that are imported or merged.</summary>
    [Fact]
    public static void AFormThatIsHeldHasTheFieldsThatCome()
    {
        var pdf = PdfDocument.Open(File());
        var form = pdf.Form;
        form.Font = PdfFontFamily.Tinos;
        pdf.Pages[0].AddField(new PdfRect(20, 20, 200, 20), new TextField("added") { Value = "one" });
        Equal("one", form["added"].Value);
        pdf.ImportPages(PdfDocument.Open(FileWithForm()));
        Equal("added, f", string.Join(", ", form.Fields.Select(field => field.Name)));
        pdf.ImportPages(PdfDocument.Open(FileWithForm()));
        Equal("added, f, f_2", string.Join(", ", form.Fields.Select(field => field.Name)));
        form["f_2"].SetValue("two");
        Assert.Same(form, pdf.Form);
        Assert.Same(PdfFontFamily.Tinos, form.Font);
        Equal("one||two", string.Join("|", RoundTrip(pdf).Form.Fields.Select(field => field.Value)));

        // Also when nothing was asked of it in between.
        pdf = PdfDocument.Open(File());
        form = pdf.Form;
        pdf.ImportPages(PdfDocument.Open(FileWithForm()));
        form.Flatten();
        True(!pdf.Catalog.ContainsKey("AcroForm"), "the form that came is flattened");

        var merged = PdfDocument.Merge(PdfDocument.Open(File()), PdfDocument.Open(FileWithForm()));
        Equal("f", Assert.Single(merged.Form.Fields).Name);
        Assert.Same(merged.Form, merged.Form);
        Assert.Empty(PdfDocument.Merge(PdfDocument.Open(File()), PdfDocument.Open(File())).Form.Fields);
    }

    /// <summary>A form that a program holds can be read while another thread is in a call of the document, as before.</summary>
    [Fact]
    public static void AFormThatIsHeldIsReadWhileTheDocumentIsInUse()
    {
        var pdf = PdfDocument.Open(FileWithForm());
        var form = pdf.Form;
        Exception? thrown = null;
        pdf.Pages[0].Graphics.DrawPath(PdfPen.Black(), null, path =>
        {
            path.MoveTo(0, 0);
            path.LineTo(9, 9);
            var other = new Thread(() => thrown = Record.Exception(() => Equal("f", Assert.Single(form.Fields).Name + form["f"].Value))) { IsBackground = true };
            other.Start();
            True(other.Join(TimeSpan.FromSeconds(60)), "it returns");
        });
        Assert.Null(thrown);
    }

    [Fact]
    public static void TheFormStaysWhenItsLastFieldGoes()
    {
        var removed = PdfDocument.Open(FileWithForm(pages: 2));
        var form = removed.Form;
        var field = form["f"];
        removed.RemovePage(0);
        for (int saved = 0; saved < 2; saved++)
        {
            Assert.Empty(form.Fields);
            Assert.Same(form, removed.Form);
            Assert.Throws<InvalidOperationException>(() => field.SetValue("x"));
            True(!RoundTrip(removed).Catalog.ContainsKey("AcroForm"), "no form is saved");
        }
        Assert.Contains("the PDF has no form fields", Assert.Throws<KeyNotFoundException>(() => form["f"]).Message);

        var flattened = PdfDocument.Open(FileWithForm());
        form = flattened.Form;
        field = form["f"];
        field.SetValue("Ada");
        form.Flatten();
        Assert.Empty(form.Fields);
        Assert.Same(form, flattened.Form);
        Assert.Contains("its form has been flattened", Assert.Throws<InvalidOperationException>(() => field.SetValue("x")).Message);
        byte[] once = Saved(flattened);
        form.Flatten();
        Assert.Equal(once, Saved(flattened));

        // And a field can come after it.
        foreach (var pdf in new[] { removed, flattened })
        {
            pdf.Pages[0].AddField(new PdfRect(20, 20, 200, 20), new TextField("f") { Value = "new" });
            Equal("new", pdf.Form["f"].Value);
            Equal("new", Assert.Single(RoundTrip(pdf).Form.Fields).Value);
        }
    }

    [Fact]
    public static void AFormThatIsThereOnlyAsXfaIsRefusedAsBefore()
    {
        var pdf = PdfDocument.Open(File(" /AcroForm <</Fields [] /XFA (x) >>"));
        Assert.Empty(pdf.Form.Fields);
        pdf = PdfDocument.Open(File(" /AcroForm <</Fields [] /XFA [(a) (b)]>>"));
        Assert.Empty(pdf.Form.Fields);
        Equal(PdfWarningKind.XfaFormNotRead, Assert.Single(pdf.Warnings).Kind);
        Assert.Throws<PdfNotSupportedException>(() => pdf.Form.Flatten());
        True(pdf.Catalog.GetDict("AcroForm")!.ContainsKey("XFA"), "it is kept");
    }

    /// <summary>A locked form is compared with its file when it is saved, for which each value is set once more: in the font the form had then.</summary>
    [Fact]
    public static void ALockedFormIsSavedWithValuesInAFontOfTheProgram()
    {
        var made = new Document();
        made.AddSection().AddTextField("name");
        var owner = PdfDocument.Open(made.Render().ToArray());
        owner.Security.Encrypt("", "owner", PdfPermissions.FillForms);
        var locked = PdfDocument.Open(owner.ToArray());
        True(!locked.Security.HasOwnerAccess, "opened as anyone does");
        var font = new PdfFontFamily(PdfFontFace.FromBytes(TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Regular"), "Japan", " 田中")));
        locked.Form.Font = font;
        locked.Form["name"].SetValue("田中");
        locked.Form.Font = null;
        Equal("田中", PdfDocument.Open(locked.ToArray()).Form["name"].Value);
        locked.Form["name"].SetValue("Ada");
        Equal("Ada", PdfDocument.Open(locked.ToArray()).Form["name"].Value);
    }
}
